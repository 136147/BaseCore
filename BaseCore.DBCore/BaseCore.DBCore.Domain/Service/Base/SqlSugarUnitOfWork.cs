using Furion.DatabaseAccessor;
using Microsoft.AspNetCore.Mvc.Filters;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    public class SqlSugarUnitOfWork : IUnitOfWork, IDisposable
    {
        private readonly ISqlSugarClient _sqlSugar;
        private bool _isTran;

        public SqlSugarUnitOfWork(ISqlSugarClient sqlSugar)
        {
            _sqlSugar = sqlSugar;
        }

        public void BeginTransaction(FilterContext context, UnitOfWorkAttribute attribute)
        {
            if (!_isTran)
            {
                _sqlSugar.Ado.BeginTran();
                _isTran = true;
            }
        }

        public void CommitTransaction(FilterContext context, UnitOfWorkAttribute attribute)
        {
            if (_isTran)
            {
                _sqlSugar.Ado.CommitTran();
                _isTran = false;
            }
        }

        public void RollbackTransaction(FilterContext context, UnitOfWorkAttribute attribute)
        {
            if (_isTran)
            {
                _sqlSugar.Ado.RollbackTran();
                _isTran = false;
            }
        }

        public void OnCompleted(FilterContext context, FilterContext resultContext)
        {
            if (_isTran)
            {
                _sqlSugar.Ado.RollbackTran();
                _isTran = false;
            }
        }

        public void Dispose()
        {
            if (_isTran)
            {
                _sqlSugar.Ado.RollbackTran();
                _isTran = false;
            }
        }
    }
}
